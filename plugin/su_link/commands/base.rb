module SketchupLink
  module Commands
    class Base
      ID_PATTERN = /\A[A-Za-z0-9_-]{1,128}\z/.freeze

      def require_keys(request, expected_keys)
        unless request.keys.sort == expected_keys.sort
          raise ArgumentError, "Request must contain only: #{expected_keys.join(', ')}."
        end
      end

      # Required keys plus the optional ones that are present.
      def require_keys_with_optional(request, required, optional)
        require_keys(request, required + optional.select { |key| request.key?(key) })
      end

      def authenticate(request)
        SketchupLink.authenticate_session(request['session_token'])
      end

      def response(command, values = {})
        { ok: true, command: command }.merge(values)
      end

      def validate_number!(value, name)
        unless value.is_a?(Numeric) && !value.is_a?(Complex) && value.finite?
          raise ArgumentError, "#{name} must be a finite number."
        end
      end

      def validate_positive_number!(value, name)
        validate_number!(value, name)
        raise ArgumentError, "#{name} must be positive." unless value > 0
      end

      def validate_id!(id, name)
        raise ArgumentError, "Invalid #{name}: #{id.inspect}." unless id.is_a?(String) && id.match?(ID_PATTERN)
      end

      # A registered PanelContainer that is present in the model.
      def container!(id, model = Sketchup.active_model)
        container = SketchupLink.object_registry.find(id)
        unless container.is_a?(PanelContainer) && container.entity(model)
          raise ArgumentError, "PanelContainer #{id} is not in the SketchUp model. Load the project first."
        end

        container
      end

      def ensure_project!(object, project_id, model = Sketchup.active_model)
        return if ProjectSync.project_of(object, model) == project_id

        raise ArgumentError, "#{object.object_type} #{object.id} belongs to another project."
      end
    end
  end
end
