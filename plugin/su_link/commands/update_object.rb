require_relative 'base'

module SketchupLink
  module Commands
    # Updates a Panel (x_mm, y_mm, z_mm, width_mm, height_mm, thickness_mm,
    # edge_front_mm, edge_back_mm, edge_left_mm, edge_right_mm) or a
    # PanelContainer (name, color).
    class UpdateObject < Base
      def execute(request)
        require_keys(request, %w[command id properties session_token])
        authenticate(request)
        properties = request['properties']
        raise ArgumentError, 'properties must be a JSON object.' unless properties.is_a?(Hash)

        properties.each do |name, value|
          if Panel::SIZE_PROPERTIES.include?(name)
            validate_positive_number!(value, name)
          elsif Panel::POSITION_PROPERTIES.include?(name)
            validate_number!(value, name)
          elsif Panel::EDGE_PROPERTIES.include?(name) && !value.nil?
            validate_positive_number!(value, name)
          end
        end

        object = SketchupLink.object_registry.update(request['id'], properties)
        response('update_object', object: object.to_h)
      end
    end
  end
end
