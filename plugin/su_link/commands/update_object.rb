require_relative 'base'

module SketchupLink
  module Commands
    # Updates a Panel (name, x_mm, y_mm, z_mm, width_mm, height_mm, thickness_mm, faces)
    # or a PanelContainer (name, color).
    class UpdateObject < Base
      def execute(request)
        require_keys(request, %i[command id properties session_token])
        authenticate(request)
        properties = request[:properties]
        raise ArgumentError, 'properties must be a JSON object.' unless properties.is_a?(Hash)

        properties.each do |name, value|
          if Panel::SIZE_PROPERTIES.include?(name)
            validate_positive_number!(value, name)
          elsif Panel::POSITION_PROPERTIES.include?(name)
            validate_number!(value, name)
          elsif name == Panel::FACES_PROPERTY
            validate_faces!(value)
          elsif name == Panel::NAME_PROPERTY
            unless value.is_a?(String) && value.strip.length.between?(1, Panel::MAX_NAME_LENGTH)
              raise ArgumentError, "name must contain 1 through #{Panel::MAX_NAME_LENGTH} characters."
            end
          end
        end

        object = SketchupLink.object_registry.update(request[:id], properties)
        response('update_object', object: object.to_h)
      end

      private

      def validate_faces!(faces)
        unless faces.is_a?(Array) || faces.is_a?(Hash)
          raise ArgumentError, 'faces must be a JSON array of face objects.'
        end

        entries = faces.is_a?(Array) ? faces : faces.map { |k, v| { number: k.to_s.to_i, edge_mm: v } }
        entries.each do |entry|
          raise ArgumentError, 'Each face entry must be a JSON object.' unless entry.is_a?(Hash)

          number = entry[:number]
          PanelFace.definition(number)
          edge_mm = entry[:edge_mm]
          validate_positive_number!(edge_mm, "faces[#{number}].edge_mm") unless edge_mm.nil?
        end
      end
    end
  end
end
